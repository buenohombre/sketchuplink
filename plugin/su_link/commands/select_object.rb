require_relative 'base'

module SketchupLink
  module Commands
    # Selects a PanelContainer, a Panel, a Drilling markup group, or an individual hole
    # markup group in SketchUp (clicked in the web page). Parent groups are opened for
    # editing so the target group itself is selected.
    class SelectObject < Base
      HOLE_ID_PATTERN = /\A(.+):hole:(\d+)\z/.freeze
      SHAPE_ID_PATTERN = /\A(.+):shape:(\d+)\z/.freeze
      FACE_ID_PATTERN = /\A(.+):face:([1-6])\z/.freeze

      def execute(request)
        require_keys(request, %i[command id session_token])
        authenticate(request)

        model = Sketchup.active_model
        registry = SketchupLink.object_registry
        id = request[:id]

        face_match = FACE_ID_PATTERN.match(id)
        if face_match
          panel = registry.find(face_match[1])
          panel_group = panel.is_a?(Panel) ? panel.entity(model) : nil
          unless panel_group
            raise ArgumentError, "Panel #{face_match[1]} is not in the SketchUp model. Load the project first."
          end

          face_number = face_match[2].to_i
          ancestor_groups = panel.ancestors.map { |container| container.entity(model) }
          su_faces = panel.face_entities(face_number, model)
          expected_selection_id = su_faces.empty? ? panel.id : id
          FaceHighlightOverlay.without_selection_clear do
            if su_faces.empty?
              set_edit_context(model, ancestor_groups)
              model.selection.clear
              model.selection.add(panel_group)
            else
              set_edit_context(model, ancestor_groups + [panel_group])
              model.selection.clear
              model.selection.add(su_faces)
            end
          end
          FaceHighlightOverlay.highlight(model, panel, face_number, expected_selection_id: expected_selection_id)
          return response('select_object', id: id)
        end

        FaceHighlightOverlay.clear(model)

        object = registry.find(id)
        if object
          group = object.entity(model)
          unless group
            raise ArgumentError, "Object #{id} is not in the SketchUp model. Load the project first."
          end

          set_edit_context(model, object.ancestors.map { |container| container.entity(model) })
          model.selection.clear
          model.selection.add(group)
          return response('select_object', id: object.id)
        end

        hole_match = HOLE_ID_PATTERN.match(id)
        drilling_id = hole_match ? hole_match[1] : id
        hole_index = hole_match ? hole_match[2].to_i : nil

        drilling = registry.find_drilling(drilling_id)
        if drilling
          panel = drilling.panel
          panel_group = panel&.entity(model)
          unless panel_group
            raise ArgumentError, "Object #{id} is not in the SketchUp model. Load the project first."
          end

          drilling_group = panel.drilling_group(drilling.id, model)
          ancestor_groups = panel.ancestors.map { |container| container.entity(model) }

          if hole_index && drilling_group
            hole_group = panel.hole_group(drilling.id, hole_index, model)
            if hole_group
              set_edit_context(model, ancestor_groups + [panel_group, drilling_group])
              model.selection.clear
              model.selection.add(hole_group)
              return response('select_object', id: id)
            end
          end

          if drilling_group
            set_edit_context(model, ancestor_groups + [panel_group])
            model.selection.clear
            model.selection.add(drilling_group)
          else
            set_edit_context(model, ancestor_groups)
            model.selection.clear
            model.selection.add(panel_group)
          end
          return response('select_object', id: id)
        end

        shape_match = SHAPE_ID_PATTERN.match(id)
        cutout_id = shape_match ? shape_match[1] : id
        shape_index = shape_match ? shape_match[2].to_i : nil

        cutout = registry.find_cutout(cutout_id)
        panel = cutout&.panel
        panel_group = panel&.entity(model)
        unless cutout && panel_group
          raise ArgumentError, "Object #{id} is not in the SketchUp model. Load the project first."
        end

        cutout_group = panel.cutout_group(cutout.id, model)
        ancestor_groups = panel.ancestors.map { |container| container.entity(model) }

        if shape_index && cutout_group
          shape_group = panel.cutout_shape_group(cutout.id, shape_index, model)
          if shape_group
            set_edit_context(model, ancestor_groups + [panel_group, cutout_group])
            model.selection.clear
            model.selection.add(shape_group)
            return response('select_object', id: id)
          end
        end

        if cutout_group
          set_edit_context(model, ancestor_groups + [panel_group])
          model.selection.clear
          model.selection.add(cutout_group)
        else
          set_edit_context(model, ancestor_groups)
          model.selection.clear
          model.selection.add(panel_group)
        end
        response('select_object', id: id)
      end

      private

      # Model#active_path= exists since SketchUp 2020.1.
      def set_edit_context(model, path)
        EditContext.safe_set_active_path(model, path)
      end
    end
  end
end

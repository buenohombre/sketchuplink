require_relative 'base'

module SketchupLink
  module Commands
    # Selects a PanelContainer, a Panel, or a Drilling markup group in SketchUp (clicked in
    # the web page). Containers (and the panel for a drilling) around a nested object are
    # opened for editing, so the target group itself is selected.
    class SelectObject < Base
      def execute(request)
        require_keys(request, %w[command id session_token])
        authenticate(request)

        model = Sketchup.active_model
        registry = SketchupLink.object_registry
        id = request['id']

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

        drilling = registry.find_drilling(id)
        panel = drilling&.panel
        panel_group = panel&.entity(model)
        unless drilling && panel_group
          raise ArgumentError, "Object #{id} is not in the SketchUp model. Load the project first."
        end

        drilling_group = panel.drilling_group(drilling.id, model)
        ancestor_groups = panel.ancestors.map { |container| container.entity(model) }
        if drilling_group
          set_edit_context(model, ancestor_groups + [panel_group])
          model.selection.clear
          model.selection.add(drilling_group)
        else
          set_edit_context(model, ancestor_groups)
          model.selection.clear
          model.selection.add(panel_group)
        end
        response('select_object', id: drilling.id)
      end

      private

      # Model#active_path= exists since SketchUp 2020.1.
      def set_edit_context(model, path)
        return unless model.respond_to?(:active_path=)
        return if path.any?(&:nil?)

        target = path.empty? ? nil : path
        model.active_path = target unless model.active_path == target
      end
    end
  end
end

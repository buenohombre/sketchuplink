require_relative 'base'

module SketchupLink
  module Commands
    # Returns the top-level PanelContainer of the selection (a selected container, a nested
    # container or a panel inside one) with all its content.
    class GetSelectedPanelContainer < Base
      def execute(request)
        require_keys(request, %i[command session_token])
        authenticate(request)

        model = Sketchup.active_model
        registry = SketchupLink.object_registry
        root = nil
        model.selection.grep(Sketchup::Group).each do |group|
          object = registry.find(group.get_attribute(DICT_NAME, 'id'))
          root = object.is_a?(PanelContainer) ? object.root_container : object&.ancestors&.first
          break if root
        end

        raise ArgumentError, 'Select a PanelContainer or a panel inside a PanelContainer.' unless root

        response('get_selected_panel_container', object: ProjectSync.container_snapshot(root, model))
      end
    end
  end
end
